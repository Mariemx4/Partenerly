-- Run only in a development DB after 001 and 002. All fixtures rolled back.
\set ON_ERROR_STOP on
BEGIN;
SET LOCAL search_path TO partnerly, public;
DO $$
DECLARE
  u uuid; v uuid; b uuid; c uuid; a uuid; bm uuid; cm uuid; am uuid;
  br uuid; cr uuid; ar uuid; ac uuid; cc uuid; campaign uuid; prop uuid; offer uuid; coll uuid; agr uuid;
  m uuid; mv uuid; caught boolean;
BEGIN
  SELECT id INTO STRICT br FROM roles WHERE workspace_type='brand' AND code='owner';
  SELECT id INTO STRICT cr FROM roles WHERE workspace_type='creator' AND code='owner';
  SELECT id INTO STRICT ar FROM roles WHERE workspace_type='agency' AND code='owner';
  INSERT INTO users(email,first_name,last_name,status,email_verified_at) VALUES ('test-owner@example.invalid','Test','Owner','active',now()) RETURNING id INTO u;
  INSERT INTO users(email,first_name,last_name,status,email_verified_at) VALUES ('test-creator@example.invalid','Test','Creator','active',now()) RETURNING id INTO v;
  INSERT INTO workspaces(type,name,slug,created_by) VALUES ('brand','Test brand','test-brand',u) RETURNING id INTO b;
  INSERT INTO workspaces(type,name,slug,created_by) VALUES ('creator','Test creator','test-creator',v) RETURNING id INTO c;
  INSERT INTO workspaces(type,name,slug,created_by) VALUES ('agency','Test agency','test-agency',u) RETURNING id INTO a;
  INSERT INTO brand_profiles(workspace_id) VALUES (b);
  INSERT INTO creator_profiles(workspace_id) VALUES (c);
  INSERT INTO agency_profiles(workspace_id,agency_type) VALUES (a,'both');
  INSERT INTO memberships(user_id,workspace_id,workspace_type,role_id) VALUES (u,b,'brand',br) RETURNING id INTO bm;
  INSERT INTO memberships(user_id,workspace_id,workspace_type,role_id) VALUES (v,c,'creator',cr) RETURNING id INTO cm;
  INSERT INTO memberships(user_id,workspace_id,workspace_type,role_id) VALUES (u,a,'agency',ar) RETURNING id INTO am;
  -- Negative: duplicate normalized personal email.
  caught:=false;
  BEGIN
    INSERT INTO users(email,first_name,last_name) VALUES ('TEST-OWNER@example.invalid','Other','Owner');
  EXCEPTION WHEN unique_violation THEN caught:=true; END;
  IF NOT caught THEN RAISE EXCEPTION 'Duplicate email was allowed'; END IF;
  -- Negative: role from wrong workspace type.
  caught:=false;
  BEGIN
    INSERT INTO memberships(user_id,workspace_id,workspace_type,role_id) VALUES (v,b,'brand',cr);
  EXCEPTION WHEN foreign_key_violation THEN caught:=true; END;
  IF NOT caught THEN RAISE EXCEPTION 'Wrong workspace role was allowed'; END IF;
  INSERT INTO actor_contexts(membership_id,acting_workspace_id,represented_workspace_id) VALUES (bm,b,b) RETURNING id INTO ac;
  INSERT INTO actor_contexts(membership_id,acting_workspace_id,represented_workspace_id) VALUES (cm,c,c) RETURNING id INTO cc;
  -- Agency mandate and scoped assignment.
  INSERT INTO agency_mandates(agency_workspace_id,represented_workspace_id,represented_type,created_by_membership_id,status) VALUES (a,b,'brand',am,'active') RETURNING id INTO m;
  INSERT INTO mandate_versions(mandate_id,version_no,starts_at,proposed_by_membership_id,accepted_by_membership_id,accepted_at,status) VALUES (m,1,now(),am,bm,now(),'accepted') RETURNING id INTO mv;
  INSERT INTO mandate_permissions(mandate_version_id,permission_code) VALUES (mv,'campaign.create');
  INSERT INTO client_assignments(membership_id,mandate_id,agency_workspace_id,assigned_by_membership_id) VALUES (am,m,a,am);
  caught:=false;
  BEGIN
    INSERT INTO client_assignments(membership_id,mandate_id,agency_workspace_id,assigned_by_membership_id) VALUES (bm,m,a,am);
  EXCEPTION WHEN foreign_key_violation THEN caught:=true; END;
  IF NOT caught THEN RAISE EXCEPTION 'Cross-agency assignment was allowed'; END IF;
  INSERT INTO campaigns(brand_workspace_id,created_actor_id,title,objective,brief,budget,starts_on,ends_on,status) VALUES (b,ac,'Test campaign','Awareness','Test brief',5000,current_date,current_date+30,'open') RETURNING id INTO campaign;
  INSERT INTO proposals(brand_workspace_id,creator_workspace_id,campaign_id,created_actor_id,status) VALUES (b,c,campaign,ac,'sent') RETURNING id INTO prop;
  INSERT INTO proposal_versions(proposal_id,version_no,author_actor_id,title,objective,total_fee,deposit_pct,starts_on,ends_on,usage_rights,revision_limit) VALUES (prop,1,ac,'Test offer','Awareness',1000.001,33.33,current_date,current_date+30,'Organic social',2) RETURNING id INTO offer;
  INSERT INTO proposal_deliverables(proposal_version_id,title,due_on) VALUES (offer,'Reel',current_date+15);
  INSERT INTO proposal_decisions(proposal_version_id,party_workspace_id,actor_id,kind) VALUES (offer,b,ac,'accept'),(offer,c,cc,'accept');
  UPDATE proposals SET status='accepted' WHERE id=prop;
  INSERT INTO collaborations(brand_workspace_id,creator_workspace_id,initial_proposal_id) VALUES (b,c,prop) RETURNING id INTO coll;
  INSERT INTO agreements(collaboration_id,proposal_id,proposal_version_id,revision_no) VALUES (coll,prop,offer,1) RETURNING id INTO agr;
  INSERT INTO payment_obligations(kind,collaboration_id,agreement_id,payer_workspace_id,payee_workspace_id,label,amount,due_on) VALUES ('creator_fee',coll,agr,b,c,'Deposit',round(1000.001*33.33/100,3),current_date),('creator_fee',coll,agr,b,c,'Balance',1000.001-round(1000.001*33.33/100,3),current_date+30);
  IF (SELECT sum(amount) FROM payment_obligations WHERE collaboration_id=coll) <> 1000.001 THEN RAISE EXCEPTION 'Amount mismatch'; END IF;
  caught:=false;
  BEGIN
    UPDATE proposal_versions SET total_fee=999 WHERE id=offer;
  EXCEPTION WHEN raise_exception THEN caught:=true; END;
  IF NOT caught THEN RAISE EXCEPTION 'Offer snapshot is mutable'; END IF;
  caught:=false;
  BEGIN
    INSERT INTO collaborations(brand_workspace_id,creator_workspace_id,initial_proposal_id) VALUES (b,c,prop);
  EXCEPTION WHEN unique_violation THEN caught:=true; END;
  IF NOT caught THEN RAISE EXCEPTION 'Duplicate collaboration was allowed'; END IF;
  RAISE NOTICE 'DDL smoke checks passed; service authorization and lifecycle tests still required';
END $$;
ROLLBACK;
